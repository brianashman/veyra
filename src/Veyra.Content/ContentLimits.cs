using System;

namespace Veyra.Content;

/// <summary>
/// Resource and safety limits applied when reading archives and parsing content files
/// (content-packs.md §10). Defaults may only be lowered for untrusted packs.
/// </summary>
public sealed record ContentLimits
{
    /// <summary>Default maximum YAML file size in bytes (4 MiB).</summary>
    public const long DefaultMaxYamlFileBytes = 4L * 1024 * 1024;

    /// <summary>Default maximum dataset file size in bytes (64 MiB).</summary>
    public const long DefaultMaxDatasetFileBytes = 64L * 1024 * 1024;

    /// <summary>Default maximum total uncompressed size of a pack in bytes (512 MiB).</summary>
    public const long DefaultMaxPackUncompressedBytes = 512L * 1024 * 1024;

    /// <summary>Default maximum number of entries in a <c>.veyrapack</c> archive (20,000).</summary>
    public const int DefaultMaxArchiveEntries = 20_000;

    /// <summary>Default maximum uncompressed-to-compressed ratio per archive entry (100:1).</summary>
    public const int DefaultMaxCompressionRatio = 100;

    /// <summary>Default maximum YAML nesting depth (64).</summary>
    public const int DefaultMaxYamlDepth = 64;

    /// <summary>Default maximum YAML node count per file (1,000,000).</summary>
    public const int DefaultMaxYamlNodes = 1_000_000;

    /// <summary>Default maximum YAML scalar length in bytes (1 MiB).</summary>
    public const int DefaultMaxScalarLengthBytes = 1024 * 1024;

    /// <summary>Gets the specification default limits.</summary>
    public static ContentLimits Default { get; } = new();

    /// <summary>Gets the maximum allowed YAML file size in bytes.</summary>
    public long MaxYamlFileBytes { get; init; } = DefaultMaxYamlFileBytes;

    /// <summary>Gets the maximum allowed dataset file size in bytes.</summary>
    public long MaxDatasetFileBytes { get; init; } = DefaultMaxDatasetFileBytes;

    /// <summary>Gets the maximum allowed total uncompressed size of a pack in bytes.</summary>
    public long MaxPackUncompressedBytes { get; init; } = DefaultMaxPackUncompressedBytes;

    /// <summary>Gets the maximum allowed number of entries in a pack archive.</summary>
    public int MaxArchiveEntries { get; init; } = DefaultMaxArchiveEntries;

    /// <summary>Gets the maximum allowed uncompressed-to-compressed ratio per archive entry.</summary>
    public int MaxCompressionRatio { get; init; } = DefaultMaxCompressionRatio;

    /// <summary>Gets the maximum allowed YAML nesting depth.</summary>
    public int MaxYamlDepth { get; init; } = DefaultMaxYamlDepth;

    /// <summary>Gets the maximum allowed total YAML nodes per file.</summary>
    public int MaxYamlNodes { get; init; } = DefaultMaxYamlNodes;

    /// <summary>Gets the maximum allowed YAML scalar length in bytes.</summary>
    public int MaxScalarLengthBytes { get; init; } = DefaultMaxScalarLengthBytes;

    /// <summary>
    /// Validates that every limit is strictly positive.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any limit is zero or negative.</exception>
    public void ValidatePositive()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxYamlFileBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxDatasetFileBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPackUncompressedBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxArchiveEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxCompressionRatio);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxYamlDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxYamlNodes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxScalarLengthBytes);
    }

    /// <summary>
    /// Returns a copy of these limits clamped so that no limit exceeds <see cref="Default"/>,
    /// ensuring untrusted packs can only configure limits downward.
    /// </summary>
    /// <returns>The clamped <see cref="ContentLimits"/> instance.</returns>
    public ContentLimits ClampToDefault()
    {
        ValidatePositive();
        return new ContentLimits
        {
            MaxYamlFileBytes = Math.Min(MaxYamlFileBytes, DefaultMaxYamlFileBytes),
            MaxDatasetFileBytes = Math.Min(MaxDatasetFileBytes, DefaultMaxDatasetFileBytes),
            MaxPackUncompressedBytes = Math.Min(MaxPackUncompressedBytes, DefaultMaxPackUncompressedBytes),
            MaxArchiveEntries = Math.Min(MaxArchiveEntries, DefaultMaxArchiveEntries),
            MaxCompressionRatio = Math.Min(MaxCompressionRatio, DefaultMaxCompressionRatio),
            MaxYamlDepth = Math.Min(MaxYamlDepth, DefaultMaxYamlDepth),
            MaxYamlNodes = Math.Min(MaxYamlNodes, DefaultMaxYamlNodes),
            MaxScalarLengthBytes = Math.Min(MaxScalarLengthBytes, DefaultMaxScalarLengthBytes),
        };
    }
}
