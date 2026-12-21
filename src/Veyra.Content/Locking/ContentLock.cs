using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Veyra.Content.Locking;

/// <summary>
/// Represents a <c>content.lock.json</c> file pinning exact pack versions and digests for a run
/// (content-packs.md §4.4).
/// </summary>
/// <param name="Format">Format identifier (must be <see cref="ExpectedFormat"/>).</param>
/// <param name="ApiVersion">API contract version (must be <see cref="ExpectedApiVersion"/>).</param>
/// <param name="Packs">The locked content packs.</param>
/// <param name="Items">The locked root content item identifiers.</param>
public sealed record ContentLock(
    string Format,
    string ApiVersion,
    IReadOnlyList<ContentLockPack> Packs,
    ContentLockItems Items)
{
    /// <summary>Expected format string for content lock files.</summary>
    public const string ExpectedFormat = "veyra.content-lock/1";

    /// <summary>Expected API version string for content lock files.</summary>
    public const string ExpectedApiVersion = "veyra/v1";

    private static readonly JsonWriterOptions _indentedLfWriterOptions = new()
    {
        Indented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.Default,
    };

    /// <summary>
    /// Serializes this lock to UTF-8 JSON bytes using source generation, LF line endings,
    /// and an explicit encoder (ADR-0010).
    /// </summary>
    /// <returns>UTF-8 encoded JSON bytes.</returns>
    public byte[] ToUtf8JsonBytes()
    {
        using MemoryStream stream = new();
        WriteTo(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Serializes this lock to a UTF-8 JSON string with LF line endings.
    /// </summary>
    /// <returns>The JSON representation of this content lock.</returns>
    public string ToJsonString()
    {
        return System.Text.Encoding.UTF8.GetString(ToUtf8JsonBytes());
    }

    /// <summary>
    /// Writes this lock as indented LF-terminated JSON to <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">The writable output stream.</param>
    public void WriteTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using Utf8JsonWriter writer = new(destination, _indentedLfWriterOptions);
        JsonSerializer.Serialize(writer, this, ContentJsonContext.Default.ContentLock);
        writer.Flush();
    }

    /// <summary>
    /// Deserializes a <see cref="ContentLock"/> from UTF-8 JSON bytes using source generation.
    /// </summary>
    /// <param name="utf8Json">The UTF-8 JSON payload.</param>
    /// <returns>The deserialized <see cref="ContentLock"/>.</returns>
    /// <exception cref="JsonException">Thrown when the JSON is invalid or missing required fields.</exception>
    public static ContentLock FromUtf8JsonBytes(ReadOnlySpan<byte> utf8Json)
    {
        ContentLock? result = JsonSerializer.Deserialize(utf8Json, ContentJsonContext.Default.ContentLock);
        return result ?? throw new JsonException("Content lock JSON must not be null.");
    }

    /// <summary>
    /// Deserializes a <see cref="ContentLock"/> from a JSON string using source generation.
    /// </summary>
    /// <param name="json">The JSON string.</param>
    /// <returns>The deserialized <see cref="ContentLock"/>.</returns>
    /// <exception cref="JsonException">Thrown when the JSON is invalid or missing required fields.</exception>
    public static ContentLock FromJsonString(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        ContentLock? result = JsonSerializer.Deserialize(json, ContentJsonContext.Default.ContentLock);
        return result ?? throw new JsonException("Content lock JSON must not be null.");
    }

    /// <summary>
    /// Deserializes a <see cref="ContentLock"/> from a UTF-8 JSON stream using source generation.
    /// </summary>
    /// <param name="source">The readable input stream.</param>
    /// <returns>The deserialized <see cref="ContentLock"/>.</returns>
    /// <exception cref="JsonException">Thrown when the JSON is invalid or missing required fields.</exception>
    public static ContentLock ReadFrom(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);

        ContentLock? result = JsonSerializer.Deserialize(source, ContentJsonContext.Default.ContentLock);
        return result ?? throw new JsonException("Content lock JSON must not be null.");
    }
}

/// <summary>
/// A single locked content pack entry in <c>content.lock.json</c>.
/// </summary>
/// <param name="Id">Pack identifier (for example <c>veyra.core</c>).</param>
/// <param name="Version">Semantic version of the pack.</param>
/// <param name="Digest">Pack digest formatted as <c>sha256:&lt;hex&gt;</c>.</param>
/// <param name="Source">Origin of the pack (for example <c>builtin</c>, <c>user</c>, or <c>cli</c>).</param>
public sealed record ContentLockPack(
    string Id,
    string Version,
    string Digest,
    string Source);

/// <summary>
/// The root content items locked for a run in <c>content.lock.json</c>.
/// </summary>
/// <param name="Blueprint">Identifier of the selected environment blueprint.</param>
/// <param name="Scenarios">Identifiers of selected scenarios in deterministic order.</param>
/// <param name="SensorPosture">Identifier of the selected sensor posture.</param>
public sealed record ContentLockItems(
    string Blueprint,
    IReadOnlyList<string> Scenarios,
    string SensorPosture);
