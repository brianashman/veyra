using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Veyra.Content.Yaml;

/// <summary>
/// Base type for immutable nodes produced by <see cref="RestrictedYamlParser"/>.
/// All scalars remain text until converted according to the content kind schema (ADR-0011).
/// </summary>
/// <param name="Position">One-based starting position of the node in the source file.</param>
public abstract record YamlValue(YamlPosition Position);

/// <summary>
/// Immutable scalar node whose value is always preserved as raw text (no implicit YAML typing).
/// </summary>
/// <param name="Value">The scalar text content.</param>
/// <param name="Position">One-based starting position in the source file.</param>
/// <param name="IsQuoted">Whether the scalar was authored with single or double quotes.</param>
public sealed record YamlScalar(string Value, YamlPosition Position, bool IsQuoted) : YamlValue(Position);

/// <summary>
/// Immutable ordered sequence node.
/// </summary>
/// <param name="Items">The sequence elements in document order.</param>
/// <param name="Position">One-based starting position in the source file.</param>
public sealed record YamlSequence(ImmutableArray<YamlValue> Items, YamlPosition Position) : YamlValue(Position);

/// <summary>
/// A single key-value entry inside a <see cref="YamlMapping"/>.
/// </summary>
/// <param name="Key">The scalar mapping key.</param>
/// <param name="Value">The associated value node.</param>
public sealed record YamlMappingEntry(YamlScalar Key, YamlValue Value);

/// <summary>
/// Immutable ordered mapping node supporting case-sensitive ordinal key lookup.
/// </summary>
public sealed record YamlMapping : YamlValue
{
    private readonly Dictionary<string, YamlValue> _index;

    /// <summary>
    /// Initializes a new <see cref="YamlMapping"/>.
    /// </summary>
    /// <param name="entries">The mapping entries in document order.</param>
    /// <param name="position">One-based starting position in the source file.</param>
    public YamlMapping(ImmutableArray<YamlMappingEntry> entries, YamlPosition position)
        : base(position)
    {
        Entries = entries;
        Dictionary<string, YamlValue> index = new(entries.Length, StringComparer.Ordinal);
        for (int i = 0; i < entries.Length; i++)
        {
            index.TryAdd(entries[i].Key.Value, entries[i].Value);
        }

        _index = index;
    }

    /// <summary>Gets the mapping entries in document order.</summary>
    public ImmutableArray<YamlMappingEntry> Entries { get; }

    /// <summary>
    /// Attempts to look up a value by its exact ordinal key name.
    /// </summary>
    /// <param name="key">The key name to look up.</param>
    /// <param name="value">The associated value when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if the key exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetValue(string key, out YamlValue? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _index.TryGetValue(key, out value);
    }

    /// <summary>
    /// Compares this mapping to another by source position and ordered entries.
    /// </summary>
    /// <param name="other">The other mapping to compare against.</param>
    /// <returns><see langword="true"/> if both mappings have the same position and entries.</returns>
    public bool Equals(YamlMapping? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Position == other.Position &&
               Entries.AsSpan().SequenceEqual(other.Entries.AsSpan());
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Position);
        for (int i = 0; i < Entries.Length; i++)
        {
            hash.Add(Entries[i]);
        }

        return hash.ToHashCode();
    }
}
