using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Veyra.Content.Yaml;

namespace Veyra.Content.Model;

/// <summary>The value kinds of a content document. YAML and JSON documents map onto the same tree (content packs: "JSON is accepted with identical structure").</summary>
public enum NodeKind
{
    /// <summary>An absent value (<c>null</c> or an empty plain scalar).</summary>
    Null,

    /// <summary>A boolean.</summary>
    Bool,

    /// <summary>An integer that fits in 64 bits.</summary>
    Whole,

    /// <summary>A non-integer number.</summary>
    Number,

    /// <summary>A string.</summary>
    Text,

    /// <summary>A sequence.</summary>
    Array,

    /// <summary>A mapping with ordered members.</summary>
    Mapping,
}

/// <summary>An immutable content document node with its source position. Equality ignores positions, so YAML → tree → JSON → tree round-trips compare equal.</summary>
public sealed class ContentNode : IEquatable<ContentNode>
{
    private ContentNode(NodeKind kind, YamlPosition position)
    {
        Kind = kind;
        Position = position;
        Items = [];
        Members = [];
    }

    /// <summary>Gets the node kind.</summary>
    public NodeKind Kind { get; }

    /// <summary>Gets the source position (1-based line and column), or the default when the node did not come from a file.</summary>
    public YamlPosition Position { get; }

    /// <summary>Gets the boolean value.</summary>
    public bool BoolValue { get; private init; }

    /// <summary>Gets the integer value.</summary>
    public long IntegerValue { get; private init; }

    /// <summary>Gets the numeric value of an <see cref="NodeKind.Number"/> or <see cref="NodeKind.Whole"/> node.</summary>
    public double NumberValue { get; private init; }

    /// <summary>Gets the string value.</summary>
    public string StringValue { get; private init; } = string.Empty;

    /// <summary>Gets the sequence items.</summary>
    public ImmutableArray<ContentNode> Items { get; private init; }

    /// <summary>Gets the mapping members in source order.</summary>
    public ImmutableArray<KeyValuePair<string, ContentNode>> Members { get; private init; }

    /// <summary>Creates a null node.</summary>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Null(YamlPosition position = default) => new(NodeKind.Null, position);

    /// <summary>Creates a boolean node.</summary>
    /// <param name="value">The value.</param>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Bool(bool value, YamlPosition position = default) => new(NodeKind.Bool, position) { BoolValue = value };

    /// <summary>Creates an integer node.</summary>
    /// <param name="value">The value.</param>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Whole(long value, YamlPosition position = default) => new(NodeKind.Whole, position) { IntegerValue = value, NumberValue = value };

    /// <summary>Creates a number node.</summary>
    /// <param name="value">The value.</param>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Number(double value, YamlPosition position = default) => new(NodeKind.Number, position) { NumberValue = value };

    /// <summary>Creates a string node.</summary>
    /// <param name="value">The value.</param>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Text(string value, YamlPosition position = default) => new(NodeKind.Text, position) { StringValue = value };

    /// <summary>Creates a sequence node.</summary>
    /// <param name="items">The items.</param>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Array(ImmutableArray<ContentNode> items, YamlPosition position = default) => new(NodeKind.Array, position) { Items = items };

    /// <summary>Creates a mapping node.</summary>
    /// <param name="members">The members in order.</param>
    /// <param name="position">The source position.</param>
    /// <returns>The node.</returns>
    public static ContentNode Mapping(ImmutableArray<KeyValuePair<string, ContentNode>> members, YamlPosition position = default) => new(NodeKind.Mapping, position) { Members = members };

    /// <summary>Converts a parsed YAML value. Unquoted scalars become booleans, integers, numbers or null; quoted scalars stay strings.</summary>
    /// <param name="value">The YAML value from the restricted parser.</param>
    /// <returns>The node.</returns>
    public static ContentNode FromYaml(YamlValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        switch (value)
        {
            case YamlScalar scalar:
                return FromScalar(scalar);
            case YamlSequence sequence:
                {
                    ImmutableArray<ContentNode>.Builder items = ImmutableArray.CreateBuilder<ContentNode>(sequence.Items.Length);
                    foreach (YamlValue item in sequence.Items)
                    {
                        items.Add(FromYaml(item));
                    }

                    return Array(items.MoveToImmutable(), sequence.Position);
                }

            case YamlMapping mapping:
                {
                    ImmutableArray<KeyValuePair<string, ContentNode>>.Builder members = ImmutableArray.CreateBuilder<KeyValuePair<string, ContentNode>>(mapping.Entries.Length);
                    foreach (YamlMappingEntry entry in mapping.Entries)
                    {
                        members.Add(new KeyValuePair<string, ContentNode>(entry.Key.Value, FromYaml(entry.Value)));
                    }

                    return Mapping(members.MoveToImmutable(), mapping.Position);
                }

            default:
                throw new ArgumentException("Unknown YAML value type.", nameof(value));
        }
    }

    /// <summary>Reads a JSON document (the same structure as YAML).</summary>
    /// <param name="utf8Json">UTF-8 JSON.</param>
    /// <returns>The tree.</returns>
    public static ContentNode FromJson(ReadOnlySpan<byte> utf8Json)
    {
        using var document = JsonDocument.Parse(utf8Json.ToArray());
        return FromElement(document.RootElement);
    }

    /// <summary>Writes the tree as compact JSON with members in source order.</summary>
    /// <returns>UTF-8 JSON bytes.</returns>
    public byte[] ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            Write(writer);
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Finds a member of a mapping.</summary>
    /// <param name="name">The member name.</param>
    /// <returns>The member value, or null.</returns>
    public ContentNode? Get(string name)
    {
        foreach (KeyValuePair<string, ContentNode> member in Members)
        {
            if (string.Equals(member.Key, name, StringComparison.Ordinal))
            {
                return member.Value;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public bool Equals(ContentNode? other)
    {
        if (other is null || Kind != other.Kind)
        {
            return false;
        }

        switch (Kind)
        {
            case NodeKind.Null:
                return true;
            case NodeKind.Bool:
                return BoolValue == other.BoolValue;
            case NodeKind.Whole:
                return IntegerValue == other.IntegerValue;
            case NodeKind.Number:
                return NumberValue.Equals(other.NumberValue);
            case NodeKind.Text:
                return string.Equals(StringValue, other.StringValue, StringComparison.Ordinal);
            case NodeKind.Array:
                if (Items.Length != other.Items.Length)
                {
                    return false;
                }

                for (int i = 0; i < Items.Length; i++)
                {
                    if (!Items[i].Equals(other.Items[i]))
                    {
                        return false;
                    }
                }

                return true;
            default:
                if (Members.Length != other.Members.Length)
                {
                    return false;
                }

                for (int i = 0; i < Members.Length; i++)
                {
                    if (!string.Equals(Members[i].Key, other.Members[i].Key, StringComparison.Ordinal) || !Members[i].Value.Equals(other.Members[i].Value))
                    {
                        return false;
                    }
                }

                return true;
        }
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ContentNode);

    /// <inheritdoc />
    public override int GetHashCode() => Kind.GetHashCode();

    private static ContentNode FromScalar(YamlScalar scalar)
    {
        if (scalar.IsQuoted)
        {
            return Text(scalar.Value, scalar.Position);
        }

        string text = scalar.Value;
        if (text.Length == 0 || text is "null" or "~")
        {
            return Null(scalar.Position);
        }

        if (text is "true")
        {
            return Bool(true, scalar.Position);
        }

        if (text is "false")
        {
            return Bool(false, scalar.Position);
        }

        if (IsPlainInteger(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
        {
            return Whole(integer, scalar.Position);
        }

        if (IsPlainNumber(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
        {
            return Number(number, scalar.Position);
        }

        return Text(text, scalar.Position);
    }

    private static bool IsPlainInteger(string text)
    {
        int i = text[0] == '-' ? 1 : 0;
        if (i >= text.Length || (text[i] == '0' && text.Length > i + 1))
        {
            return false;
        }

        for (; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPlainNumber(string text)
    {
        int i = text[0] == '-' ? 1 : 0;
        int digits = 0;
        int dots = 0;
        for (; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsAsciiDigit(c))
            {
                digits++;
            }
            else if (c == '.' && dots++ == 0 && digits > 0)
            {
                continue;
            }
            else
            {
                return false;
            }
        }

        return digits > 0 && dots == 1 && text[^1] != '.';
    }

    private static ContentNode FromElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    ImmutableArray<KeyValuePair<string, ContentNode>>.Builder members = ImmutableArray.CreateBuilder<KeyValuePair<string, ContentNode>>();
                    foreach (JsonProperty property in element.EnumerateObject())
                    {
                        members.Add(new KeyValuePair<string, ContentNode>(property.Name, FromElement(property.Value)));
                    }

                    return Mapping(members.ToImmutable());
                }

            case JsonValueKind.Array:
                {
                    ImmutableArray<ContentNode>.Builder items = ImmutableArray.CreateBuilder<ContentNode>();
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        items.Add(FromElement(item));
                    }

                    return Array(items.ToImmutable());
                }

            case JsonValueKind.String:
                return Text(element.GetString()!);
            case JsonValueKind.True:
                return Bool(true);
            case JsonValueKind.False:
                return Bool(false);
            case JsonValueKind.Number:
                return element.TryGetInt64(out long integer) && !element.GetRawText().Contains('.', StringComparison.Ordinal) ? Whole(integer) : Number(element.GetDouble());
            default:
                return Null();
        }
    }

    private void Write(Utf8JsonWriter writer)
    {
        switch (Kind)
        {
            case NodeKind.Null:
                writer.WriteNullValue();
                break;
            case NodeKind.Bool:
                writer.WriteBooleanValue(BoolValue);
                break;
            case NodeKind.Whole:
                writer.WriteNumberValue(IntegerValue);
                break;
            case NodeKind.Number:
                writer.WriteRawValue(FormatNumber(NumberValue));
                break;
            case NodeKind.Text:
                writer.WriteStringValue(StringValue);
                break;
            case NodeKind.Array:
                writer.WriteStartArray();
                foreach (ContentNode item in Items)
                {
                    item.Write(writer);
                }

                writer.WriteEndArray();
                break;
            default:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, ContentNode> member in Members)
                {
                    writer.WritePropertyName(member.Key);
                    member.Value.Write(writer);
                }

                writer.WriteEndObject();
                break;
        }
    }

    private static string FormatNumber(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal) ? text : text + ".0";
    }

    /// <inheritdoc />
    public override string ToString() => Encoding.UTF8.GetString(ToJson());
}
